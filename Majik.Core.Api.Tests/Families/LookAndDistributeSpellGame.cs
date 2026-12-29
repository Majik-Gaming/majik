using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.CardText.Families.SpellInstructionRows;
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
        "look at the top five cards of your library. Put five of them into your hand and the rest on the bottom of your library in any order",
        "look at the top four cards of your library. Put one of them into your hand and the rest on the bottom of your library",
        "look at the top three cards of your library. Put one of them into your hand, put one of them on the bottom of your library, and exile one of them. You may cast the exiled card this turn",
        "look at the top three cards of your library. Put one of them into your hand, put one of them on the bottom of your library, and exile one of them. You may play the exiled card until your next turn",
        "reveal the top three cards of your library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
        "look at the top three cards of target player's library. Put one of those cards into your hand, one into your graveyard, and one on the bottom of your library",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        const string start = "look at the top ";
        var count = CardCount.Read(words.AsSpan(start.Length,
            words.IndexOf(" of your library", StringComparison.Ordinal) - start.Length), extended: true)!.Value;
        var handPart = words[(words.IndexOf(". Put ", StringComparison.Ordinal) + ". Put ".Length)..];
        var handWord = handPart.Split(' ', 2)[0];
        var keep = handWord == "one" ? 1 : CardCount.Read(handWord + " cards", extended: true)!.Value;
        var chosen = words.EndsWith("in any order", StringComparison.Ordinal);
        var random = words.EndsWith("in a random order", StringComparison.Ordinal);
        var exile = words.EndsWith("play the exiled card this turn", StringComparison.Ordinal);
        var toGraveyard = words.Contains(", one into your graveyard,", StringComparison.Ordinal);
        var drawn = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        var expected = casters.Select(caster =>
        {
            var cards = caster.Zones.Library.CardsView.ToArray();
            var shown = cards.Take(count).ToArray();
            var hand = shown.TakeLast(keep).ToArray();
            for (var i = 0; i < keep; i++)
            {
                var expectedOffer = shown.Take(shown.Length - i).ToArray();
                game.Script(caster).QueueLibraryPick(options =>
                {
                    options.Should().Equal(expectedOffer);
                    return expectedOffer[^1];
                });
            }
            if (chosen) game.Script(caster).QueueChoice(options =>
            {
                options.Should().Equal(shown.Take(count - keep));
                return options.Reverse().ToArray();
            });
            if (count == 3 && !chosen && !random) game.Script(caster).QueueLibraryPick(options =>
            {
                options.Should().Equal(shown.Take(2));
                return shown[0];
            });
            IReadOnlyList<ICard> top = count == 3 && !toGraveyard && !chosen && !random && !exile ? [shown[0]] : [];
            IEnumerable<ICard> bottom = chosen ? shown.Take(count - keep).Reverse()
                : random ? shown.Take(count - keep) : [shown[count == 2 || exile ? 0 : 1]];
            return (Caster: caster, Hand: hand, Second: shown[exile ? 1 : 0],
                Order: top.Concat(cards.Skip(count)).Concat(bottom).Select(card => card.InstanceId).ToArray());
        }).ToArray();

        return new(
            () => Describe(expected.Select(row => $"{row.Hand.All(card => card.Zone == ZoneType.Hand)}:{SecondZone(row.Second, row.Caster)}:"
                + OrderOf(row.Caster.Zones.Library.CardsView.Select(card => card.InstanceId))), drawn.Count, revealed.Count),
            Describe(expected.Select(row => $"{true}:{(exile ? ZoneType.Exile : toGraveyard ? ZoneType.Graveyard : ZoneType.Library)}:"
                + OrderOf(row.Order)), 0, 0));

        string OrderOf(IEnumerable<Guid> cards)
        {
            if (!random) return string.Join(",", cards);
            var observed = cards.ToArray();
            return string.Join(",", observed.SkipLast(count - keep).Concat(observed.TakeLast(count - keep).Order()));
        }

        ZoneType SecondZone(ICard card, Player caster)
        {
            if (exile && card is Card exiled && exiled.RuntimeExileCastAllowedCaster != caster) return ZoneType.None;
            var replaced = toGraveyard && game.Players.Any(player => player.Zones.Battlefield.CardsView
                .Any(permanent => permanent.Name == ScenarioKit.GraveyardReplacement));
            return replaced ? card.Zone == ZoneType.Exile ? ZoneType.Graveyard : ZoneType.None : card.Zone;
        }

        static string Describe(IEnumerable<string> placements, int draws, int reveals) =>
            $"{draws}/{reveals} {string.Join(" | ", placements)}";
    }

}
