using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class GraveyardCastSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "operand/random library bottom", "zone replacement", ReadTime.Resolve),
            "Endurance", Citation("Endurance", 3), "ability[0].Effect", new EffectDef.GraveyardToLibraryBottom(0),
            typeof(EvokeLinesInAGameTests), nameof(EvokeLinesInAGameTests.TheGraveyardMoveLetsTheCommanderOwnerChooseTheCommandZone),
            [2], ["Isamaru, Hound of Konda", "Opt"]),
        new(new("triggered", "operand/copied graveyard card", "other faces", ReadTime.Resolve),
            "Demilich", Citation("Demilich", 2), "ability[0].Effect", new EffectDef.ExileThenCastCopy(0),
            typeof(ResolvingCastCostsInAGameTests), nameof(ResolvingCastCostsInAGameTests.Demilich_ASplitCardCopyIsCastAsEitherHalf),
            [], ["Wear // Tear", "Glorious Anthem"]),
        new(new("triggered", "operand/copied graveyard card", "additional price", ReadTime.Pay),
            "Demilich", Citation("Demilich", 2), "ability[0].Effect", new EffectDef.ExileThenCastCopy(0),
            typeof(ResolvingCastCostsInAGameTests), nameof(ResolvingCastCostsInAGameTests.Demilich_PaysTheCopiesKickerAndDealsFourDamage),
            [], ["Burst Lightning"]),
    ];

    private static string Citation(string name, int number)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == number);
        var reader = new TriggeredLineFamily();
        return reader.Cite(reader.Read(card, line)!);
    }
}
