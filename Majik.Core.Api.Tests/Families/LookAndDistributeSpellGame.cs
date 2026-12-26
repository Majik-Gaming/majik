using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LookAndDistributeSpellGame : BoardSpellGame
{
    internal const string RowId = "look-and-distribute";
    internal override string Row => RowId;
    internal override string Words =>
        "look at the top three cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library";

    internal override IEnumerable<string> OtherWords =>
    [
        "look at the top four cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
        "look at the top three cards of your library. Put up to one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
        "look at the top three cards of your library. Put one of those cards into your hand, one into exile, and one on the bottom of your library",
        "look at the top three cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the top of your library",
        "look at the top three cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library. draw a card",
        "reveal the top three cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
        "look at the top three cards of target player's library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var two = words.StartsWith("look at the top two ", StringComparison.Ordinal);
        var toGraveyard = words.Contains(", one into your graveyard,", StringComparison.Ordinal);
        var drawn = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var expected = casters.Select(caster =>
        {
            var cards = caster.Zones.Library.CardsView.ToArray();
            var count = two ? 2 : 3;
            var shown = cards.Take(count).ToArray();
            var hand = shown[^1];
            game.Script(caster).QueueLibraryPick(options =>
            {
                options.Should().Equal(shown);
                return hand;
            });
            if (!two) game.Script(caster).QueueLibraryPick(options =>
            {
                options.Should().Equal(shown.Take(2));
                return shown[0];
            });
            IReadOnlyList<ICard> top = two || toGraveyard ? [] : [shown[0]];
            return (Caster: caster, Hand: hand, Second: shown[0],
                Order: top.Concat(cards.Skip(count)).Append(shown[two ? 0 : 1]).Select(card => card.InstanceId).ToArray());
        }).ToArray();

        return new(
            () => Describe(expected.Select(row => $"{row.Hand.Zone}:{SecondZone(row.Second)}:"
                + OrderOf(row.Caster.Zones.Library.CardsView.Select(card => card.InstanceId))), drawn.Count, revealed.Count),
            Describe(expected.Select(row => $"{ZoneType.Hand}:{(toGraveyard ? ZoneType.Graveyard : ZoneType.Library)}:"
                + OrderOf(row.Order)), 0, 0));

        ZoneType SecondZone(ICard card)
        {
            var replaced = toGraveyard && game.Players.Any(player => player.Zones.Battlefield.CardsView
                .Any(permanent => permanent.Name == ScenarioKit.GraveyardReplacement));
            return replaced ? card.Zone == ZoneType.Exile ? ZoneType.Graveyard : ZoneType.None : card.Zone;
        }

        static string Describe(IEnumerable<string> placements, int draws, int reveals) =>
            $"{draws}/{reveals} {string.Join(" | ", placements)}";
    }

    private static string OrderOf(IEnumerable<Guid> cards) => string.Join(",", cards);
}
