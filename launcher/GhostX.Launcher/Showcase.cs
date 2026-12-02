using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media.Imaging;

namespace GhostX.Launcher;

/// <summary>
/// 런처 왼쪽 전시 영역 데이터 — launcher/GhostX.Launcher/Showcase/showcase.json.
/// 만드는 쪽 = 작업자 WEB 의 tools/site/gen_showcase.py (형식 설명 = HANDOFF WEB 절). 런처는 version 1 을 읽는다.
/// 그림 경로는 asset_root(docs/showcase) 기준("icons/x.png", "img/hero.png") — csproj 가 docs/showcase/{icons,img}/*.png 를 Showcase/... 리소스로 넣는다.
/// 주요 칸: hero(image · tag · title · lead · about · copyright · copyright_note · keys · tiles · headers) · families
///          · phases · combine[](a · b · result · chance) · create[](weapon · req_level · seed · materials) · story(intro · terms · part1.chapters · part2)
/// </summary>
public sealed class Showcase
{
    public int Version { get; set; }
    [JsonPropertyName("asset_root")] public string AssetRoot { get; set; } = "";
    public HeroData Hero { get; set; } = new();
    public List<Family> Families { get; set; } = new();
    public List<Phase> Phases { get; set; } = new();
    public List<Recipe> Combine { get; set; } = new();
    public List<CreateRow> Create { get; set; } = new();
    public StoryData Story { get; set; } = new();
    /// <summary>실행 사양 탭 (QA 3-1 #2) — 없으면(옛 showcase.json) 탭에 이유 표시</summary>
    public SpecsData? Specs { get; set; }
    /// <summary>요괴병기 도감 탭 (전시 피드백 W9) — 1차 요괴병기 전부</summary>
    public List<DogamEntry> Dogam { get; set; } = new();
    /// <summary>재화 · 상점 탭 (전시 피드백 W8) — 원 · BP · GP 안내 + NPC 상점별 판매 목록</summary>
    public CurrencyData? Currency { get; set; }
    public List<Shop> Shops { get; set; } = new();
    /// <summary>도감 탭 NPC · 몬스터 (피드백 #41) — 1차만, 그림 = 변환 모델 렌더 (icon "" = 그림 없음)</summary>
    [JsonPropertyName("npc_dogam")] public List<NpcEntry> NpcDogam { get; set; } = new();
    [JsonPropertyName("mob_dogam")] public List<MobEntry> MobDogam { get; set; } = new();
    /// <summary>도감 탭 아이템 (#30) — 나오는 1차 몬스터가 떨어뜨리는 1차 아이템 → 떨어뜨리는 몬스터(이름 · 레벨 · 나오는 곳). 확률은 싣지 않음</summary>
    [JsonPropertyName("drop_items")] public List<DropItem> DropItems { get; set; } = new();

    // ---- NPC · 몬스터 도감 (#41)
    public sealed class NpcPlace
    {
        public string Map { get; set; } = "";
        public List<string> Fn { get; set; } = new();
        /// <summary>이 자리 NPC 가 상점 탭에 있으면 그 NPC 번호 (0 = 없음)</summary>
        public int Shop { get; set; }
    }
    public sealed class NpcEntry
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "";
        public string Desc { get; set; } = "";
        public List<NpcPlace> Places { get; set; } = new();
        public List<string> Fn { get; set; } = new();
        public List<string> Missions { get; set; } = new();
        public List<string> Quests { get; set; } = new();
        [JsonPropertyName("quest_count")] public int QuestCount { get; set; }
    }
    public sealed class MobVariant
    {
        /// <summary>몬스터 번호 (같은 이름 여러 번호 중 이 줄)</summary>
        public string Id { get; set; } = "";
        public int Level { get; set; }
        public bool Boss { get; set; }
        [JsonPropertyName("bp_min")] public int BpMin { get; set; }
        [JsonPropertyName("bp_max")] public int BpMax { get; set; }
        public List<string> Places { get; set; } = new();
        /// <summary>이 번호 몬스터의 드롭 아이템 이름 (#30)</summary>
        public List<string> Drops { get; set; } = new();
    }
    // ---- 아이템 드롭 찾기 (#30)
    public sealed class DropFrom
    {
        /// <summary>몬스터 도감 항목 id (MobEntry.Id — 누르면 그 몬스터 상세)</summary>
        public string Mob { get; set; } = "";
        public string Name { get; set; } = "";
        public int Level { get; set; }
        public bool Boss { get; set; }
        public List<string> Places { get; set; } = new();
    }
    public sealed class DropItem
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "";
        public List<DropFrom> From { get; set; } = new();
    }
    public sealed class MobEntry
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "";
        public bool Boss { get; set; }
        [JsonPropertyName("lv_min")] public int LvMin { get; set; }
        [JsonPropertyName("lv_max")] public int LvMax { get; set; }
        [JsonPropertyName("bp_min")] public int BpMin { get; set; }
        [JsonPropertyName("bp_max")] public int BpMax { get; set; }
        public List<string> Places { get; set; } = new();
        public List<string> Drops { get; set; } = new();
        [JsonPropertyName("drop_more")] public int DropMore { get; set; }
        public List<MobVariant> Variants { get; set; } = new();
    }

    // ---- 요괴병기 도감 (W9)
    public sealed class Stat { public string Name { get; set; } = ""; public int Value { get; set; } }
    public sealed class WSkill { public string Key { get; set; } = ""; public string Name { get; set; } = ""; public int Gp { get; set; } public double Cooldown { get; set; } }
    public sealed class Evolve { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public int Level { get; set; } public bool Phase1 { get; set; } }
    public sealed class GetWay { public string How { get; set; } = ""; public string Text { get; set; } = ""; public string Tab { get; set; } = ""; public string Weapon { get; set; } = ""; }
    public sealed class UsedIn { public string With { get; set; } = ""; public string Result { get; set; } = ""; }
    public sealed class DogamEntry
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Code { get; set; } = "";
        public string Type { get; set; } = "";
        public string Family { get; set; } = "";
        public string Icon { get; set; } = "";
        public int Atk { get; set; }
        public int Def { get; set; }
        [JsonPropertyName("base_level")] public int BaseLevel { get; set; }
        [JsonPropertyName("req_level")] public int ReqLevel { get; set; }
        public List<Stat> Stat { get; set; } = new();
        public string Desc { get; set; } = "";
        public List<WSkill> Skills { get; set; } = new();
        [JsonPropertyName("evolve_to")] public Evolve? EvolveTo { get; set; }
        public List<GetWay> Get { get; set; } = new();
        [JsonPropertyName("used_in")] public List<UsedIn> UsedIn { get; set; } = new();
    }

    // ---- 재화 · 상점 (W8)
    public sealed class CurrencyCard
    {
        public string Name { get; set; } = "";
        public string Kicker { get; set; } = "";
        public string Brush { get; set; } = "";
        public string What { get; set; } = "";
        public List<string> Earn { get; set; } = new();
        public List<string> Spend { get; set; } = new();
    }
    public sealed class CurrencyData { public string Note { get; set; } = ""; public List<CurrencyCard> Cards { get; set; } = new(); }
    public sealed class ShopItem { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Icon { get; set; } = ""; public string Kind { get; set; } = ""; public long Price { get; set; } }
    public sealed class Shop
    {
        public string Npc { get; set; } = "";
        public string Name { get; set; } = "";
        public string Map { get; set; } = "";
        public string Currency { get; set; } = "";
        public string Label { get; set; } = "";
        /// <summary>칩 글자 (같은 이름 NPC 가 두 곳이면 위치를 붙임)</summary>
        public string Chip { get; set; } = "";
        public List<ShopItem> Items { get; set; } = new();
    }

    // ---- 실행 사양 (est = 실측 · 공식 근거 없는 값 → 「추정」 표시)
    public sealed class SpecRow
    {
        public string Label { get; set; } = "";
        public string Min { get; set; } = "";
        public string Rec { get; set; } = "";
        public string Value { get; set; } = "";
        [JsonPropertyName("min_est")] public bool MinEst { get; set; }
        [JsonPropertyName("rec_est")] public bool RecEst { get; set; }
        public bool Est { get; set; }
        public string Basis { get; set; } = "";
    }
    public sealed class SpecTable { public string Title { get; set; } = ""; public string Sub { get; set; } = ""; public List<SpecRow> Rows { get; set; } = new(); public string Missing { get; set; } = ""; }
    public sealed class SpecsData { public string Note { get; set; } = ""; public SpecTable Remake { get; set; } = new(); public SpecTable? Original { get; set; } }

    // ---- hero
    // 지표 줄(meta) · 특징 카드(features)는 전시 피드백 W4 · W1(2026-11-29)로 삭제 — 대신 copyright 한 줄
    public sealed class Key { [JsonPropertyName("key")] public string Name { get; set; } = ""; public string Action { get; set; } = ""; }
    public sealed class HeroData
    {
        public string Image { get; set; } = "";
        [JsonPropertyName("image_wide")] public string ImageWide { get; set; } = "";
        public Dictionary<string, string> Tiles { get; set; } = new();
        public Dictionary<string, string> Headers { get; set; } = new();
        public string Tag { get; set; } = "";
        public string Title { get; set; } = "";
        public string Lead { get; set; } = "";
        public string About { get; set; } = "";
        /// <summary>대문 아래 제작자 표기 (사용자 문구 그대로) · 원작 권리 표기</summary>
        public string Copyright { get; set; } = "";
        [JsonPropertyName("copyright_note")] public string CopyrightNote { get; set; } = "";
        public List<Key> Keys { get; set; } = new();
    }

    public sealed class Family { public string Id { get; set; } = ""; public string Name { get; set; } = ""; }

    // 원작과 다른 점(changes)은 전시 피드백 W2(2026-11-29)로 탭과 함께 삭제

    public sealed class Phase
    {
        public string Name { get; set; } = "";
        public string Content { get; set; } = "";
        public string Scale { get; set; } = "";
        public string Level { get; set; } = "";
        public string Note { get; set; } = "";
    }

    // ---- 합성 · 생성
    public sealed class Thing { public string Id { get; set; } = ""; public string Name { get; set; } = ""; public string Family { get; set; } = ""; public string Icon { get; set; } = ""; public int Count { get; set; } }
    public sealed class Recipe { public Thing A { get; set; } = new(); public Thing B { get; set; } = new(); public Thing Result { get; set; } = new(); public int Chance { get; set; } = 100; }
    public sealed class CreateRow
    {
        public Thing Weapon { get; set; } = new();
        [JsonPropertyName("req_level")] public int ReqLevel { get; set; }
        public Thing Seed { get; set; } = new();
        public List<Thing> Materials { get; set; } = new();
    }

    // ---- 스토리
    public sealed class Term { [JsonPropertyName("term")] public string Name { get; set; } = ""; public string Text { get; set; } = ""; }
    public sealed class Mission { public int Id { get; set; } public string Title { get; set; } = ""; public int Level { get; set; } public bool Maze { get; set; } public string Text { get; set; } = ""; }
    public sealed class Chapter
    {
        public string Title { get; set; } = "";
        public string Level { get; set; } = "";
        public string Range { get; set; } = "";
        public string Image { get; set; } = "";
        public Mission? Lead { get; set; }
        public List<Mission> Missions { get; set; } = new();
    }
    public sealed class Part1 { public string Title { get; set; } = ""; public string Text { get; set; } = ""; public List<Chapter> Chapters { get; set; } = new(); }
    public sealed class Part2 { public string Title { get; set; } = ""; public string Text { get; set; } = ""; public string Quote { get; set; } = ""; [JsonPropertyName("quote_from")] public string QuoteFrom { get; set; } = ""; }
    public sealed class StoryData
    {
        public string Source { get; set; } = "";
        public List<string> Intro { get; set; } = new();
        public List<Term> Terms { get; set; } = new();
        public Part1 Part1 { get; set; } = new();
        public Part2? Part2 { get; set; }
    }

    // ---------------------------------------------------------------- 읽기

    const string ResourceUri = "pack://application:,,,/Showcase/showcase.json";
    const string Missing = "전시 데이터(Showcase/showcase.json)가 런처에 들어 있지 않습니다. python -I -X utf8 tools/site/gen_showcase.py 로 만든 뒤 런처를 다시 빌드하세요.";

    /// <summary>리소스의 showcase.json. 없거나 깨졌으면 (null, 이유) — 화면에 이유를 보이고 로그에 오류.</summary>
    public static (Showcase? data, string? error) Load()
    {
        try
        {
            var info = Application.GetResourceStream(new Uri(ResourceUri));
            if (info == null) return (null, Missing);
            using var s = info.Stream;
            var opt = new JsonSerializerOptions(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };
            opt.Converters.Add(new LooseStringConverter());
            var d = JsonSerializer.Deserialize<Showcase>(s, opt);
            if (d == null) return (null, "전시 데이터가 비어 있습니다.");
            if (d.Version != 1) return (null, $"전시 데이터 형식 version {d.Version} 을 모릅니다 (런처는 1).");
            return (d, null);
        }
        catch (IOException) { return (null, Missing); }
        catch (Exception e) { return (null, $"전시 데이터를 읽지 못했습니다: {e.Message}"); }
    }

    /// <summary>id · family 처럼 숫자로도 문자열로도 올 수 있는 칸을 문자열로</summary>
    sealed class LooseStringConverter : JsonConverter<string>
    {
        public override string Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
        {
            JsonTokenType.String => r.GetString() ?? "",
            JsonTokenType.Number => r.TryGetInt64(out var l) ? l.ToString() : r.GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            JsonTokenType.Null => "",
            _ => throw new JsonException($"문자열 칸에 {r.TokenType}"),
        };
        public override void Write(Utf8JsonWriter w, string v, JsonSerializerOptions o) => w.WriteStringValue(v);
    }

    static readonly Dictionary<string, BitmapImage?> Cache = new();

    /// <summary>"icons/x.png" → 리소스 그림. 없으면 null + 오류 로그 (한 번만)</summary>
    public static BitmapImage? Image(string rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) return null;
        if (Cache.TryGetValue(rel, out var b)) return b;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri("pack://application:,,,/Showcase/" + rel.Replace('\\', '/').TrimStart('/'));
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            Cache[rel] = bmp;
        }
        catch (Exception e)
        {
            LauncherEnv.Error($"전시 그림 없음: {rel} ({e.Message})");
            Cache[rel] = null;
        }
        return Cache[rel];
    }
}
