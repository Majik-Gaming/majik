using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ActivatedRevealDamageSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:activated-reveal-damage(;{T}: Each player reveals the top card of their library%2C then draws a card. "
        + "Alexander deals X damage to a random opponent%2C where X is the greatest mana value among cards revealed this way.)";
    private const string Damage = "ability[0].Effect.Then.Steps[1].Then";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("operand/chosen player", "player hexproof", "Recipient", new Affected.ChosenPlayer(),
            nameof(ActivatedRevealDamageInAGameTests.ThePrintedAbilityDamagesItsOnlyOpponentThroughHexproofAndPrevention),
            [], ["Leyline of Sanctity", "Air Elemental"]),
        Case("operand/chosen player", "departed player", "Recipient", new Affected.ChosenPlayer(),
            nameof(ActivatedRevealDamageInAGameTests.DepartureBeforeResolutionRemovesThatLibraryFromTheReveal),
            [], ["Air Elemental", "Grizzly Bears"]),
        Case("operand/revealed top maximum", "other faces", "Amount", new QuantityDef.RevealedTopMaxManaValue(),
            nameof(ActivatedRevealDamageInAGameTests.LibraryCharacteristicsAndNoCardGiveTheRulesManaValue),
            ["Wear // Tear", 3], ["Wear // Tear"]),
    ];

    private static SecondEffectGame Case(string role, string property, string leaf, object node,
        string method, object[] row, string[] helpers) =>
        new(new(ActivatedRevealDamageFamily.FamilyName, role, property, ReadTime.Resolve),
            ActivatedRevealDamageInAGameTests.Alexander, Citation, Damage + "." + leaf, node,
            typeof(ActivatedRevealDamageInAGameTests), method, row, helpers);
}
