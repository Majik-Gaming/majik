using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RevealToMatchSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "operand/reveal until matching card", "library order", ReadTime.Resolve),
            "Treasure Hunt", "family:spell-instruction(reveal-to-match;"
                + "reveal cards from the top of your library until you reveal a nonland card%2C then put all cards revealed this way into your hand)",
            "spell.Effect", new EffectDef.RevealToMatch(RevealMatch.Nonland, RevealHitDestination.Hand, RevealRemainderDestination.Hand),
            typeof(RevealToMatchCopyGame), nameof(RevealToMatchCopyGame.OriginalRevealsThePrefixLeftByItsCopy), [4], ["Reverberate"]),
    ];
}

public sealed class RevealToMatchCopyGame
{
    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OriginalRevealsThePrefixLeftByItsCopy(int seats)
    {
        using var game = new TestGame(new(Deck: ["Forest", "Hill Giant", "Swamp", "Grizzly Bears", "Island"]),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var library = you.Zones.Library.CardsView.ToArray();
        var revealed = game.Record<CardRevealedEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        await ScenarioKit.CastAndCopy(game, you, you, "Treasure Hunt", "1U");

        Assert.Equal(library[..4], revealed.Select(e => e.Card));
        Assert.Equal<ICard>(library[..4], you.Zones.Hand.CardsView);
        Assert.Same(library[4], Assert.Single(you.Zones.Library.CardsView));
        Assert.Empty(drawn);
    }
}
