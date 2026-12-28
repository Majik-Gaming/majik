using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealTopCastInstructionGame : TriggerInstructionGame
{
    internal const string Counted = "reveal the top card of your library. You may cast that card without paying its mana "
        + "cost if that spell's mana value is equal to or less than the number of differently named lands you control. "
        + "If it's a land card, you may put it onto the battlefield tapped. If that card is still on top of your library, draw a card";
    internal const string Lesser = "reveal the top card of your library. You may cast it without paying its mana cost "
        + "if it's a spell with lesser mana value. If you don't cast it, put it into your hand";
    internal const string Odd = "reveal the top card of your library. You may cast it without paying its mana cost "
        + "if its mana value is odd. If you don't cast it, draw a card";

    internal override string Id => "reveal-top-cast";
    internal override IReadOnlyList<string> Words => [Counted, Lesser, Odd];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => words switch
    {
        Counted when at is SelfEntryOrAttackEventGame => null,
        Lesser when at is YourCastEventGame && OrdinalCastGame.IsOrdinal(head) => null,
        Odd when at is SelfAttackEventGame => null,
        _ => "CR 603.2, 608.2c: this continuation is proved with its printed event shape.",
    };

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        LookAndTakeEffectGame.Stock(game, you, ["Forest"]);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var top = you.Zones.Library.CardsView[0];
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Equal(1, times);
            var reveal = Assert.Single(reveals);
            Assert.Same(you, reveal.Player);
            Assert.Same(top, reveal.Card);
            Assert.Null(reveal.Viewers);
            Assert.Equal(words == Counted ? ZoneType.Battlefield : ZoneType.Hand, top.Zone);
            if (words == Counted) Assert.True(Assert.IsAssignableFrom<Permanent>(top).IsTapped);
            if (words == Odd) Assert.Same(top, Assert.Single(draws).Card);
            else Assert.Empty(draws);
        };
    }
}
