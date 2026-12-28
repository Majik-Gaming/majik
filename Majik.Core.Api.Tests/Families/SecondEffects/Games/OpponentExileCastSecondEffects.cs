using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class OpponentExileCastSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("other faces", ReadTime.Resolve, nameof(OpponentExileCastInAGameTests.AProposedSpellFaceDeterminesEligibilityAndXIsZero),
            [4, "Wear // Tear", 1], "Wear // Tear", "Glorious Anthem"),
        Game("additional price", ReadTime.Pay, nameof(OpponentExileCastInAGameTests.AFreeCastStillRequiresTheCardsDiscardCost),
            [4, 2], "Cathartic Reunion", "Forest"),
        Game("committed exile object", ReadTime.Resolve,
            nameof(OpponentExileCastInAGameTests.ReplacedMovesAndLaterIncarnationsDoNotRejoinTheBatch),
            [4, true], "Opt", "Divination"),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string test, object[] row, params string[] helpers)
    {
        const string name = "Lieutenant Nyota Uhura";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new ActivatedOpponentExileCastFamily();
        var reading = family.Read(card, PrintedLines.Of(card).Single(line => line.Number == 1).Text)!;
        var activation = (ActivatedAbilityDef)family.Define(reading)!.Value[0];
        return new(new(family.Name, "operand/exiled batch", property, time), name, family.Cite(reading),
            "ability[0].Effect", activation.Effect, typeof(OpponentExileCastInAGameTests), test, row, helpers);
    }
}
