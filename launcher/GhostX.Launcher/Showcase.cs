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
