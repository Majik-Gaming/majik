using FluentAssertions;

using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class LookAndDistributeSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "operand/private library look", "library order", ReadTime.Resolve),
            "Moment of Truth",
            "family:spell-instruction(look-and-distribute;look at the top three cards of your library. Put one of those cards into your hand%2C one into your graveyard%2C and one on the bottom of your library)",
            "spell.Effect", new EffectDef.LookAndDistribute(3, Seq.Of(
                EffectDef.LookDestination.Hand, EffectDef.LookDestination.Graveyard, EffectDef.LookDestination.Bottom)),
            typeof(LookAndDistributeCopyGame), nameof(LookAndDistributeCopyGame.OriginalLooksAtTheLibraryLeftByItsCopy),
            [4], ["Reverberate"]),
    ];
}

public sealed class LookAndDistributeCopyGame
{
    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OriginalLooksAtTheLibraryLeftByItsCopy(int seats)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library.Take(5).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var cards = you.Zones.Library.CardsView.ToArray();
        var moved = game.Record<CardMovedEvent>();

        await ScenarioKit.CastAndCopy(game, you, you, "Moment of Truth", "1U");

        you.Zones.Hand.CardsView.Should().Equal(cards[0], cards[3]);
        you.Zones.Library.CardsView.Should().Equal(cards[2]);
        moved.Where(move => move.FromZone == ZoneType.Library).Select(move => move.ToZone)
            .Should().Equal(ZoneType.Hand, ZoneType.Graveyard, ZoneType.Hand, ZoneType.Graveyard);
        you.Zones.Graveyard.CardsView.Where(card => cards.Contains(card)).Should().Equal(cards[1], cards[4]);
    }
}
