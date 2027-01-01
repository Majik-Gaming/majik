using System.Reflection;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests;

/// <summary>An assertion in a subscriber on a <see cref="GameFacade"/>'s bus fails its test in every
/// configuration. Without the sink of <c>ProvingGamesInitializer</c> it passed in Release, which CI runs.</summary>
public sealed class FacadeSubscriberFailureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedAssertionIsReportedAtTheEndOfTheTest(bool fromTheRunningGame)
    {
        var hook = new CheckSubscriberFailuresAttribute();
        var method = typeof(FacadeSubscriberFailureTests).GetMethod(nameof(AFailedAssertionIsReportedAtTheEndOfTheTest))!;
        hook.Before(method);
        var facade = GameFacade.Create("Alice", "Bob", Array.Empty<ICard>(), Array.Empty<ICard>());
        var failed = false;
        facade.EventBus.SubscribeAll(_ =>
        {
            if (failed) return;
            failed = true;
            Assert.Fail("facade subscriber");
        });
        if (fromTheRunningGame) await facade.StartAsync();
        else facade.EventBus.Publish(new GameStartedEvent());

        var failure = Assert.Throws<FailException>(() => hook.After(method));
        Assert.Contains("facade subscriber", failure.Message);
    }
}
