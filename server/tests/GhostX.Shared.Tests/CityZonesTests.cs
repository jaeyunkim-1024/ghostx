using System.Linq;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.Shared.Tests;

/// <summary>원작 시티맵·월드맵 표 (23-원작_UI_창.md §3-2·3-3, 중국판 exe 0x76f040) · 출구 목적지 route 우선 (MAPUI)</summary>
public class CityZonesTests
{
    [Fact]
    public void Field_buttons_match_original_exe_table()
    {
        var seoul = CityZones.SeoulFields.Where(f => f.Kind == CityZones.FieldKind.Map).ToDictionary(f => f.Index, f => f.MapId);
        Assert.Equal(new[] { 120, 131, 141, 101, 151, 160, 170, 175, 190, 144 }, Enumerable.Range(1, 10).Select(i => seoul[i]));
        Assert.Equal(181, seoul[13]);
        Assert.Equal(CityZones.FieldKind.Tower, CityZones.SeoulFields[10].Kind);
        Assert.Equal(CityZones.FieldKind.Airport, CityZones.SeoulFields[11].Kind);
        Assert.Equal(new[] { 210, 220, 225, 232 }, CityZones.TibetFields.Take(4).Select(f => f.MapId));
        Assert.Equal(CityZones.FieldKind.Tower, CityZones.TibetFields[4].Kind);
        Assert.Equal(CityZones.FieldKind.Airport, CityZones.TibetFields[5].Kind);
        Assert.Equal(CityZones.Tibet, CityZones.ZoneOf(210));
        Assert.Equal(CityZones.Seoul, CityZones.ZoneOf(120));
        Assert.True(CityZones.IsFieldOf(CityZones.Seoul, 131));
        Assert.False(CityZones.IsFieldOf(CityZones.Seoul, 210));
        Assert.Equal(5000, CityZones.FlightFare);
    }

    [Fact]
    public void Exit_destination_uses_route_then_code()
    {
        var a = new WalkArea(103, new System.Collections.Generic.List<WalkArea.Rect>
        {
            new WalkArea.Rect { X0 = 0, X1 = 1, Z0 = 0, Z1 = 1, Code = 1102, RouteToMap = 101 },
            new WalkArea.Rect { X0 = 2, X1 = 3, Z0 = 0, Z1 = 1, Code = 2104 },
        }, new System.Collections.Generic.List<WalkArea.Box>());
        Assert.Equal(101, a.DestinationOf(1102));
        Assert.Equal(104, a.DestinationOf(2104));
    }

    [Fact]
    public void Map_ui_messages_are_registered_in_my_range()
    {
        Assert.Equal(0x0110, MessageRegistry.CityMapMove);
        Assert.Equal(0x0111, MessageRegistry.WorldMapMove);
        Assert.Equal(MessageRegistry.CityMapMove, MessageRegistry.IdOf(typeof(C2S_CityMapMove)));
        Assert.Equal(MessageRegistry.WorldMapMove, MessageRegistry.IdOf(typeof(C2S_WorldMapMove)));
    }
}
