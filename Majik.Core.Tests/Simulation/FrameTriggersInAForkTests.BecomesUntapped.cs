using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Primitives;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingUntapNamesTheSameControllerAcrossTwoForks(bool stacked)
    {
        using var live = Game();
        var land = (Permanent)live.Place(live.Bob, "Forest");
        for (var i = 0; i < 3; i++) live.Place(live.Carol, "Island", Majik.Core.Zones.ZoneType.Library);
        live.Place(live.Alice, "Mesmeric Orb");
        using (live.Game.EnterScope())
        {
            Fx.Tap(land, live.Bob).Should().BeTrue();
            Fx.Untap(land).Should().BeTrue();
            land.ChangeController(live.Carol);
        }
        if (stacked) await StackAsync(live);
        var before = Fingerprint(live.Game);

        var copy = Copy(live.Game, supplied: true);
        var child = Copy(copy.Game, supplied: true);
        foreach (var fork in new[] { copy, child })
        {
            fork.State.IsComplete.Should().BeTrue();
            await DriveAsync(fork);
            // CR 608.2h: "that permanent's controller" is its controller as the ability resolves.
            fork.Game.Players[2].Zones.Graveyard.CardsView.Should().ContainSingle();
            fork.Game.Players[1].Zones.Graveyard.CardsView.Should().BeEmpty();
        }
        Fingerprint(live.Game).Should().Be(before);
        await DriveAsync(live);
        Outcome(live.Game).Should().Be(Outcome(child.Game));
    }
}
