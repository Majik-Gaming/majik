using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.TestSupportGuards;

/// <summary>#5190 — the bound a test's wait ends at, and the report a hang gives.</summary>
[Trait("Category", "Guard")]
public sealed class HangGuardTests
{
    [Fact]
    public void TheBound_IsFiveMinutes_AndAnAttributeCanTakeIt()
    {
        HangGuard.Bound.Should().Be(TimeSpan.FromMilliseconds(HangGuard.BoundMilliseconds));
        HangGuard.Bound.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void AHang_NamesWhatWasWaitedFor_TheBound_AndTheThreadPool()
    {
        var hung = HangGuard.Hung("the checkpoint, 7 prompts answered");

        hung.Message.Should().Contain("the checkpoint, 7 prompts answered")
            .And.Contain(HangGuard.Bound.ToString())
            .And.MatchRegex(@"Thread pool: \d+ threads, \d+ work items pending");
    }
}
