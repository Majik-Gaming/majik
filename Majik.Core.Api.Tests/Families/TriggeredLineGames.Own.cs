using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using FluentAssertions;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    // A slice's own effect judges the seats and what it names; every other permanent is as it was.
    private static void CompareOwn(TestGame game, Player you, TriggeredWords words, Moment moment, Snap snap, int firings,
        IReadOnlySet<ICard>? sacrificed)
    {
        var own = words.Own!;
        own.Check(game, you, words, moment.Named, SacrificePriceFixture.AfterPayment(game, moment.Snap.Seats, sacrificed), snap.Seats, firings);
        // CR 120.3a: damage is told from lost life, for each seat it is dealt to.
        if (own.DamageTo(game, you, words) is { } dealt)
            for (var seat = 0; seat < game.Players.Count; seat++)
                (snap.Damage[seat] - moment.Snap.Damage[seat]).Should().Be(firings * (dealt.Sum() - dealt[seat]),
                    $"damage to the opponents of {game.Players[seat].Name} after '{words.Trigger}'");
        if (words.Looks.Count > 0)
            Looked(game).Skip(moment.Snap.Looked).Should().Equal(Enumerable.Repeat(words.Looks, firings).SelectMany(looks => looks).Select(look => (you, look)),
                $"scries and surveils after '{words.Trigger}'");
        var addedToGraveyard = 0;
        if (own is MillTriggeredEffectGame)
        {
            var seat = game.Players.ToList().IndexOf(you);
            addedToGraveyard = snap.Seats[seat].Graveyard.Count - moment.Snap.Seats[seat].Graveyard.Count;
        }

        foreach (var (permanent, was) in moment.States.Where(state => !moment.Named.Contains(state.Key)))
        {
            if (sacrificed?.Contains(permanent) == true || own.ChangesUnnamed(permanent)) continue;
            snap.States.Should().ContainKey(permanent, $"{permanent.Name} is not named");
            var (power, toughness) = own.UnnamedStatChange(permanent, you, moment.Named, firings);
            // CR 611.3a, 613.4c: an Aura on this creature still reads its controller's changing graveyard.
            if (addedToGraveyard != 0)
                power -= addedToGraveyard * permanent.Attachments.Count(aura => aura.Controller == you && moment.States.ContainsKey(aura)
                    && EmbeddedCardRepository.Shared.GetByName(aura.Name)?.OracleText?.Contains(
                        "Enchanted creature gets -X/-0, where X is the number of cards in your graveyard.", StringComparison.Ordinal) == true);
            snap.States[permanent].Should().Be(was with { Power = was.Power + power, Toughness = was.Toughness + toughness },
                $"{permanent.Name} is not named");
        }
    }
}
