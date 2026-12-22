namespace Majik.Bot.Tests;

public sealed class ZzRemoteProbeTests
{
    [Xunit.Fact]
    public void Deliberate_failure() => Xunit.Assert.Fail("temporary probe: this failure is expected");
}
