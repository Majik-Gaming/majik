using System.Globalization;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the counted-amount row: each seat has its own number of creatures, and each spell's controller
/// counts their own as it resolves (CR 109.5, 608.2h). No creature there has power 4, so a ferocious paragraph beside the
/// line does nothing.</summary>
internal sealed class CountedAmountSpellGame : BoardSpellGame
{
    internal override string Row => "counted";

    internal override string Words => "draw a card for each creature you control";

    internal override IEnumerable<string> OtherWords =>
        ["draw a card", "draw a card for each creature", "you gain 2 life"];

    internal override bool TargetsAnOpponent(string words) => CountedWords.Of(words)?.TargetsOpponent == true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var counted = CountedWords.Of(words) ?? throw new ArgumentException($"'{words}' has no games.", nameof(words));
        counted.Arrange(game);
        var seats = game.Players.ToList();
        var target = counted.TargetsPlayer ? foe : null;
        var creature = counted.TargetsCreature ? (Permanent)game.Place(foe, "Giant Spider") : null;
        foreach (var seat in seats)
        {
            seat.GainLife(40);
            for (var i = 0; i < 24; i++) game.Place(seat, "Island", ZoneType.Library);
        }

        // What each caster's spell does, taken before any resolves: the spell is on the stack, not in a hand or graveyard,
        // and resolving one changes nothing the other counts.
        // The second caster's copier has resolved into their graveyard by the time the copy does.
        var casts = casters.Select((caster, nth) => (caster,
            does: counted.Does(counted.Count(game, caster, creature) + (nth == 1 && counted.CountsAnyCardInAGraveyard ? 1 : 0)))).ToList();
        var expected = string.Join(" ", seats.Select(seat => Row(
            seat.Zones.Hand.GetCards().Count() + casts.Where(c => c.caster == seat).Sum(c => c.does.Drawn),
            seat.LifeTotal + casts.Sum(c => counted.LifeChange(game, c.caster, seat, target, c.does)))));
        return new(() => string.Join(" ", seats.Select(seat => Row(seat.Zones.Hand.GetCards().Count(), seat.LifeTotal))), expected)
        {
            Chosen = creature is not null ? [creature] : target is not null ? [target] : [],
        };

        static string Row(int hand, int life) => $"{hand}/{life}";
    }
}
