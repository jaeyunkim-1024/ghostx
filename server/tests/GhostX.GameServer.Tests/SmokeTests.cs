using GhostX.Server.Core;

namespace GhostX.GameServer.Tests;

public class SmokeTests
{
    [Fact]
    public void Server_core_is_referenced() => Assert.Equal("GhostX", ServerInfo.Name);
}
