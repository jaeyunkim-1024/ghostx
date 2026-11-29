using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>요괴병기 생성 한 줄 (data/arm_create.csv — 원작 list_arm level·item·itemcnt, GX-Seed)</summary>
    public sealed class ArmCreateDef
    {
        public int WeaponId { get; set; }
        /// <summary>생성 조건 레벨 (원작 list_arm level, 캐릭터 레벨이 이보다 낮으면 s_00506)</summary>
        public int ReqLevel { get; set; }
        /// <summary>도감 등록에 쓰는 GX-Seed 아이템</summary>
        public int Seed { get; set; }
        public List<(int ItemId, int Count)> Materials { get; } = new List<(int, int)>();
        /// <summary>원작 list_arm comment (생성 창 설명)</summary>
        public string Comment { get; set; } = "";
    }

    /// <summary>요괴병기 합성 한 줄 (data/arm_combine.csv). A·B 순서 무관</summary>
    public sealed class ArmCombineDef
    {
        public int A { get; set; }
        public int B { get; set; }
        public int Result { get; set; }
        /// <summary>같은 재료 안에서의 확률 (%)</summary>
        public float Chance { get; set; }
    }

    /// <summary>생성 재료·GX-Seed 아이콘 (원작 icon_item 시트 "열 행", 출처 판)</summary>
    public sealed class ItemIconDef
    {
        public int ItemId { get; set; }
        public string Origin { get; set; } = "";
        public int OrigId { get; set; }
        public string Png { get; set; } = "";
    }

    /// <summary>
    /// 요괴병기 메뉴 생성·합성 표 (tools/data/gen_arm_menu.py 가 만듦). 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// </summary>
    public sealed partial class GameData
    {
        /// <summary>요괴병기 id → 생성 조건·재료 (생성 탭 목록)</summary>
        public Dictionary<int, ArmCreateDef> ArmCreates { get; } = new Dictionary<int, ArmCreateDef>();
        /// <summary>GX-Seed 아이템 id → 요괴병기 id (도감 등록)</summary>
        public Dictionary<int, int> SeedWeapons { get; } = new Dictionary<int, int>();
        public List<ArmCombineDef> ArmCombines { get; } = new List<ArmCombineDef>();
        /// <summary>생성 재료·시드 아이콘 (arm_items.csv) — 클라 표시용</summary>
        public Dictionary<int, ItemIconDef> ItemIcons { get; } = new Dictionary<int, ItemIconDef>();

        /// <summary>재료 두 요괴병기의 합성 결과 목록 (순서 무관, 없으면 빈 목록)</summary>
        public List<ArmCombineDef> CombinesOf(int a, int b) =>
            ArmCombines.Where(c => (c.A == a && c.B == b) || (c.A == b && c.B == a)).ToList();

        static void LoadArmMenu(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "arm_items.csv").Rows)
            {
                var i = new ItemDef { Id = r.Int("id"), Name = r.Str("name"), Type = r.Enum<ItemType>("type"), Stack = r.Int("stack") };
                d.Put(d.Items, i.Id, i, r);
                d.ItemIcons[i.Id] = new ItemIconDef { ItemId = i.Id, Origin = r.Str("origin"), OrigId = r.Int("orig_id"), Png = r.Str("png") };
            }
            foreach (var r in Table(texts, "arm_create.csv").Rows)
            {
                var c = new ArmCreateDef { WeaponId = r.Int("weapon_id"), ReqLevel = r.Int("req_level"), Seed = r.Int("seed"), Comment = r.StrOr("comment", "") };
                foreach (var part in r.Str("materials").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var xy = part.Split('x');
                    if (xy.Length != 2 || !int.TryParse(xy[0], out var item) || !int.TryParse(xy[1], out var cnt))
                        throw new GameDataException($"{r.Where}: materials '{part}' 는 \"아이템x개수\" 여야 함");
                    c.Materials.Add((item, cnt));
                }
                d.Put(d.ArmCreates, c.WeaponId, c, r);
                if (c.Seed != 0)
                {
                    if (d.SeedWeapons.ContainsKey(c.Seed)) d.LoadIssues.Add($"{r.Where}: 시드 {c.Seed} 가 두 요괴병기에 쓰임");
                    else d.SeedWeapons[c.Seed] = c.WeaponId;
                }
            }
            foreach (var r in Table(texts, "arm_combine.csv").Rows)
                d.ArmCombines.Add(new ArmCombineDef { A = r.Int("a"), B = r.Int("b"), Result = r.Int("result"), Chance = r.Float("chance") });
            RenameSeeds(d);
        }

        static readonly System.Text.RegularExpressions.Regex SeedPrefix =
            new System.Text.RegularExpressions.Regex(@"^\s*GX-seed\s*:\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        static readonly System.Text.RegularExpressions.Regex SeedSerial =
            new System.Text.RegularExpressions.Regex(@"^(GX-\d+[A-Z]*)\s+(.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        /// <summary>한자 괄호 "(破軍星)" — 원작 이름 정리용</summary>
        static readonly System.Text.RegularExpressions.Regex HanjaParen =
            new System.Text.RegularExpressions.Regex(@"\s*\([^)]*[㐀-鿿豈-﫿][^)]*\)");

        /// <summary>
        /// 시드 화면 이름 = "요괴병기 이름(원작 시드 번호)" 예 비류(GX-101W) — 사용자 결정 2026-11-30 ("GX-seed :" 접두어 뺌).
        /// 리메이크 요괴병기가 있으면(arm_create seed) 그 요괴병기 이름, 없으면 원작 이름(한자 괄호 정리). 번호 없는 원작 이름은 이름만.
        /// csv 는 원작 이름 그대로 둠 (gen_arm_menu.py · gen_items.py 생성물).
        /// </summary>
        static void RenameSeeds(GameData d)
        {
            foreach (var it in d.Items.Values)
            {
                if (it.Type != ItemType.Seed) continue;
                it.Name = SeedDisplayName(it.Name,
                    d.SeedWeapons.TryGetValue(it.Id, out var wid) && d.Items.TryGetValue(wid, out var w) ? w.Name : null);
            }
        }

        /// <summary>원작 시드 이름 "GX-seed : GX-101W 비류(飛流)" + 리메이크 요괴병기 이름 → "비류(GX-101W)"</summary>
        public static string SeedDisplayName(string original, string? weaponName)
        {
            var rest = SeedPrefix.Replace(original ?? "", "").Trim();
            string? serial = null;
            var m = SeedSerial.Match(rest);
            if (m.Success) { serial = m.Groups[1].Value; rest = m.Groups[2].Value.Trim(); }
            var name = !string.IsNullOrWhiteSpace(weaponName) ? weaponName!.Trim() : HanjaParen.Replace(rest, "").Trim();
            if (name.Length == 0) name = rest;
            return serial != null ? $"{name}({serial})" : name;
        }

        /// <summary>요괴병기 메뉴 표 검사 (GameDataValidator 가 부름)</summary>
        internal static void ValidateArmMenu(GameData d, List<string> e)
        {
            bool IsWeapon(int id) => d.Items.TryGetValue(id, out var it) && it.Type == ItemType.Weapon;
            foreach (var c in d.ArmCreates.Values)
            {
                string w = $"arm_create.csv 요괴병기 {c.WeaponId}";
                if (!IsWeapon(c.WeaponId)) e.Add($"{w}: items.csv 무기가 아님");
                if (c.ReqLevel < 1) e.Add($"{w}: req_level {c.ReqLevel} 이상");
                if (!d.Items.TryGetValue(c.Seed, out var s) || s.Type != ItemType.Seed) e.Add($"{w}: 시드 {c.Seed} 가 seed 아이템이 아님 → tools/data/gen_arm_menu.py");
                if (c.Materials.Count == 0) e.Add($"{w}: 재료 없음");
                foreach (var (item, cnt) in c.Materials)
                {
                    if (!d.Items.ContainsKey(item)) e.Add($"{w}: 재료 {item} 이 아이템 표에 없음 → tools/data/gen_arm_menu.py");
                    if (cnt < 1) e.Add($"{w}: 재료 {item} 개수 {cnt}");
                }
            }
            foreach (var g in d.ArmCombines.GroupBy(c => (Math.Min(c.A, c.B), Math.Max(c.A, c.B))))
            {
                string w = $"arm_combine.csv {g.Key.Item1}+{g.Key.Item2}";
                foreach (var c in g)
                {
                    if (!IsWeapon(c.A) || !IsWeapon(c.B) || !IsWeapon(c.Result)) e.Add($"{w}: 재료·결과 {c.A}·{c.B}→{c.Result} 중 items.csv 무기가 아닌 것이 있음");
                    if (c.A == c.B) e.Add($"{w}: 같은 요괴병기 두 개는 원작 조합표에 없음");
                }
                var sum = g.Sum(c => c.Chance);
                if (Math.Abs(sum - 100f) > 0.01f) e.Add($"{w}: 확률 합 {sum} ≠ 100");
            }
            foreach (var ic in d.ItemIcons.Values)
            {
                if (ic.Origin != "KR" && ic.Origin != "CN") e.Add($"arm_items.csv {ic.ItemId}: origin 은 KR/CN");
                var p = ic.Png.Split(' ');
                if (p.Length != 2 || !int.TryParse(p[0], out _) || !int.TryParse(p[1], out _)) e.Add($"arm_items.csv {ic.ItemId}: png '{ic.Png}' 는 \"열 행\"");
            }
        }
    }
}
