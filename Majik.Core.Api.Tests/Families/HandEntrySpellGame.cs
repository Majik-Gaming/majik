using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the hand-entry row: each controller of the spell puts the card of the printed kind from their own
/// hand, and no other card of any hand moves (CR 109.5, 608.2d).</summary>
internal sealed class HandEntrySpellGame : BoardSpellGame
{
    internal override string Row => "hand-entry";
    internal override string Words => "you may put a green creature card from your hand onto the battlefield";

    internal override IEnumerable<string> OtherWords =>
    [
        "you may put a green creature card from your graveyard onto the battlefield",
        "you may put a green creature card from your hand onto the battlefield attacking",
        "put a green creature card from your hand onto the battlefield",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var (noun, tapped) = HandCards.Read(words);
        var (match, miss) = HandCards.Of(noun);
        var chosen = new List<(Player Seat, Card Card)>();
        var kept = new List<Card>();
        foreach (var caster in casters.Distinct())
        {
            // One card for each spell that resolves, another of the kind that stays, and one that is not of it.
            var spells = casters.Count(c => c == caster);
            for (var i = 0; i < spells; i++)
            {
                var card = HandCards.Hold(game, caster, match);
                chosen.Add((caster, card));
                game.Script(caster).QueueFromHand(card);
            }

            kept.Add(HandCards.Hold(game, caster, miss));
        }

        foreach (var other in game.Players.Where(seat => !casters.Contains(seat))) kept.Add(HandCards.Hold(game, other, match));
        string Now(Card card) => $"{card.Owner!.Name}:{card.Name}:{card.Zone}:{card is Permanent { IsTapped: true }}";
        string Observe() => string.Join(" ", chosen.Select(c => Now(c.Card)).Concat(kept.Select(Now)));
        return new(Observe, string.Join(" ",
            chosen.Select(c => $"{c.Seat.Name}:{c.Card.Name}:{ZoneType.Battlefield}:{tapped}")
                .Concat(kept.Select(c => $"{c.Owner!.Name}:{c.Name}:{ZoneType.Hand}:False"))));
    }
}
