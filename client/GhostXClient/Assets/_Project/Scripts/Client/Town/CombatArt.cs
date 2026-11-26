using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>데미지 숫자 종류 (구분 규칙은 원작, 그리는 모양은 프로젝트 UI 디자인)</summary>
    public enum DamageFont
    {
        /// <summary>몬스터가 받은 일반 데미지 — 흰색 (확인: 영상 362·248·241)</summary>
        Mob,
        /// <summary>스킬 데미지 — 자홍 (추정: 스킬 쓸 때만 보임, 영상 93·395)</summary>
        Skill,
        /// <summary>캐릭터가 받은 데미지 — 빨강 (추정: 파일 이름)</summary>
        Char,
        /// <summary>HP 회복 — 초록 (추정: 파일 이름)</summary>
        Hp,
        /// <summary>골드(GP) — 주황 (추정: 파일 이름)</summary>
        Gp,
    }

    /// <summary>
    /// 원작 전투 UI 그림을 잘라 Sprite 로 (Resources/GhostXCombatUI, 에디터 메뉴 '전투 UI 그림 반입' 이 복사).
    /// 자르는 범위 = 원작 interface/combo.xml 의 source rect (위가 0 인 좌표 → Unity 는 아래가 0 이라 뒤집음).
    /// 그림이 없으면 null — 호출하는 쪽이 글자로 대신 그린다.
    /// </summary>
    public static class CombatArt
    {
        const string Folder = "GhostXCombatUI/";

        static bool s_loaded;
        static Sprite[] s_comboDigits;
        static Sprite s_comboWord, s_critical, s_miss;
        static readonly Dictionary<DamageFont, Sprite[]> s_fonts = new Dictionary<DamageFont, Sprite[]>();

        /// <summary>combo.png 숫자 0~9 (combo.xml ID_COMBO_SPR_NUMBER: 0 0 704 64 → 64×64 칸)</summary>
        public static Sprite[] ComboDigits { get { Load(); return s_comboDigits; } }
        /// <summary>파란 "COMBO" (combo.xml ID_COMBO_SPR_COMBO: 0 89 130 119)</summary>
        public static Sprite ComboWord { get { Load(); return s_comboWord; } }
        /// <summary>"CRITICAL" (combo.xml ID_COMBO_SPR_CRITICALMISS: 143 86 399 121 의 앞 128칸)</summary>
        public static Sprite Critical { get { Load(); return s_critical; } }
        /// <summary>"MISS!!" (같은 범위의 뒤 128칸 — 표시 너비가 128 이라 두 칸으로 봄)</summary>
        public static Sprite Miss { get { Load(); return s_miss; } }

        /// <summary>데미지 숫자 0~9 (atkd_num_*.png 320×32 → 32×32 칸)</summary>
        public static Sprite[] Digits(DamageFont f) { Load(); return s_fonts.TryGetValue(f, out var d) ? d : null; }

        /// <summary>
        /// 사용 중단 (사용자 결정 2026-11-25: "동작·상호작용은 원본, 그래픽·디자인·렌더는 내가 설정한대로").
        /// 원작 비트맵(combo.png · atkd_num_*.png)은 쓰지 않는다 → 모든 값 null → TownHud 가 프로젝트 글꼴로 그림.
        /// 자르는 코드는 기록용으로 남김. 다시 켜려면 UseOriginalArt = true (사용자 승인 필요)
        /// </summary>
        static readonly bool UseOriginalArt = false;

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            if (!UseOriginalArt) return;
            var combo = Resources.Load<Texture2D>(Folder + "combo");
            if (combo != null)
            {
                s_comboDigits = Strip(combo, 0, 0, 64, 64, 10);
                s_comboWord = Cut(combo, 0, 89, 130, 30);
                s_critical = Cut(combo, 143, 86, 128, 35);
                s_miss = Cut(combo, 271, 86, 128, 35);
            }
            Font(DamageFont.Mob, "atkd_num_mob");
            Font(DamageFont.Skill, "atkd_num_skill");
            Font(DamageFont.Char, "atkd_num_char");
            Font(DamageFont.Hp, "atkd_num_hp");
            Font(DamageFont.Gp, "atkd_num_gp");
        }

        static void Font(DamageFont f, string file)
        {
            var t = Resources.Load<Texture2D>(Folder + file);
            if (t != null) s_fonts[f] = Strip(t, 0, 0, 32, 32, 10);
        }

        static Sprite[] Strip(Texture2D t, int x, int yTop, int w, int h, int count)
        {
            var r = new Sprite[count];
            for (int i = 0; i < count; i++) r[i] = Cut(t, x + i * w, yTop, w, h);
            return r;
        }

        /// <summary>yTop = 그림 위에서부터 (원작 xml 좌표)</summary>
        static Sprite Cut(Texture2D t, int x, int yTop, int w, int h)
        {
            var rect = new Rect(x, t.height - yTop - h, w, h);
            if (rect.xMax > t.width || rect.yMin < 0) return null;
            return Sprite.Create(t, rect, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }
}
