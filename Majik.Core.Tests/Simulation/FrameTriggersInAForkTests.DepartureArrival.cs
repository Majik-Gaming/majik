using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WatchedDepartureKeepsTheExactArrivalAcrossForks(bool stacked)
    {
        using var live = Game();
        var bear = (Permanent)live.Place(live.Bob, "Grizzly Bears");
        var card = bear.InstanceId;
        var watcher = Bearer(live.Alice, new TriggerDef.ObjectLeaves(TriggerPlayer.AnOpponent,
            ObjectFilter.Is(CardType.Creature), DepartureEvent.Dies),
            new EffectDef.ReturnFromGraveyard(new Affected.ArrivedAfterDeparture(), new ReturnTo.Battlefield(Tapped: true)));
        live.Place(live.Alice, watcher);
        var before = Copy(live.Game, supplied: true);
        var copiedBear = before.Game.Players[1].Zones.Battlefield.GetCards().Single(c => c.InstanceId == card);
        using (before.Game.EnterScope()) before.Game.Services.Zones.MoveCard(copiedBear, ZoneType.Battlefield, ZoneType.Graveyard);
        await DriveAsync(before);
        Check(before.Game, returns: true);

        live.Leave(bear, ZoneType.Graveyard);
        if (stacked) await StackAsync(live);
        var saved = Copy(live.Game, supplied: true);
        saved.State.IsComplete.Should().BeTrue();
        var sibling = Copy(saved.Game, supplied: true);
        var former = sibling.Game.Players[1].Zones.Graveyard.GetCards().Single(c => c.InstanceId == card);
        using (sibling.Game.EnterScope())
        {
            sibling.Game.Services.Zones.MoveCard(former, ZoneType.Graveyard, ZoneType.Exile);
            sibling.Game.Services.Zones.MoveCard(former, ZoneType.Exile, ZoneType.Graveyard);
        }

        await DriveAsync(sibling);
        await DriveAsync(saved);
        await DriveAsync(live);
        Check(sibling.Game, returns: false);
        Check(saved.Game, returns: true);
        Check(live.Game, returns: true);
        Fingerprint(saved.Game).Should().Be(Fingerprint(live.Game));

        void Check(Majik.Core.Game.Game game, bool returns)
        {
            var cards = game.Players[0].Zones.Battlefield.GetCards().Where(c => c.InstanceId == card);
            if (returns) Assert.True(Assert.IsAssignableFrom<Permanent>(Assert.Single(cards)).IsTapped);
            else Assert.Empty(cards);
        }
    }
}
