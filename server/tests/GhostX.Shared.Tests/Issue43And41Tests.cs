using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Tests;

/// <summary>
/// GitHub #43 채팅 입력 중 「...」 말풍선 (C2S/S2C_ChatTyping 0x0112 · 0x0113, 프로토콜 38) ·
/// #41 시티맵 지역 단추 몬스터 레벨 범위 (CityZones.RegionLevelRange — spawns × monsters level, 보스 뺌) — 2026-12-03
/// </summary>
public class Issue43And41Tests
{
    static GameData Repo()
    {
        var d = TestRepo.Root();
        if (d == null) throw new DirectoryNotFoundException("리포 data/ 폴더를 찾지 못함");
        return GameData.LoadAndValidate(n => { var p = Path.Combine(d.FullName, "data", n); return File.Exists(p) ? File.ReadAllText(p) : null; });
    }

    static CityZones.Field F(string name, int zone = CityZones.Seoul)
    {
        foreach (var f in CityZones.FieldsOf(zone)) if (f.Name == name) return f;
        throw new InvalidOperationException(name);
    }

    [Fact]
    public void Chat_typing_messages_registered_with_protocol_38()
    {
        Assert.True(GxVersion.Protocol >= 38);
        var (id, body) = MessageRegistry.Serialize(new C2S_ChatTyping { Typing = true });
        Assert.Equal((ushort)0x0112, id);
        Assert.True(Assert.IsType<C2S_ChatTyping>(MessageRegistry.Deserialize(id, body)).Typing);
        var (id2, body2) = MessageRegistry.Serialize(new S2C_ChatTyping { EntityId = 77, Typing = false });
        Assert.Equal((ushort)0x0113, id2);
        var back = Assert.IsType<S2C_ChatTyping>(MessageRegistry.Deserialize(id2, body2));
        Assert.Equal(77, back.EntityId);
        Assert.False(back.Typing);
    }

    [Fact]
    public void Region_level_range_from_spawns_without_boss()
    {
        var d = Repo();
        (int, int)? R(string name, int zone = CityZones.Seoul) => CityZones.RegionLevelRange(d, F(name, zone));
        Assert.Equal((3, 3), R("쇼핑타운"));
        Assert.Equal((4, 5), R("지하수로"));          // 지하수로 북 135~137 은 안 넣음 (12-03 추천으로 정함)
        Assert.Equal((6, 7), R("시민의 숲"));
        Assert.Equal((12, 14), R("강남역"));
        Assert.Equal((12, 23), R("알섬호수"));        // 알섬공원 164~165 는 안 넣음
        Assert.Equal((33, 51), R("수련의 방"));       // 181 입구엔 배치 없음 → 방 182~188 덧붙임
        Assert.Equal((32, 35), R("빼마사원", CityZones.Tibet));
        Assert.Null(R("요괴왕의 탑"));
        Assert.Null(R("비행장"));
        // 맵 단추 지역은 모두 배치가 있어야 함 (없으면 클라가 Error 로그)
        foreach (var f in CityZones.SeoulFields.Concat(CityZones.TibetFields))
            if (f.Kind == CityZones.FieldKind.Map) Assert.NotNull(CityZones.RegionLevelRange(d, f));
        Assert.Equal("Lv. 3", CityZones.LevelRangeText(3, 3));
        Assert.Equal("Lv. 12~14", CityZones.LevelRangeText(12, 14));
    }
}
