using GhostX.Shared;

namespace GhostX.Shared.Tests;

public class VersionTests
{
    [Fact]
    public void Protocol_version_is_positive() => Assert.True(GxVersion.Protocol > 0);
}
