using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ExactXRemovalSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:targeted-removal-spell(destroy;X target artifacts)";
    private static TargetSpec Slot => TargetPhraseFamily.Describe(new TargetSpec(
        Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 0, int.MaxValue, TargetRules.None).ExactlyX());

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("targeted-removal-spell", "target/exact count", "cost increase", ReadTime.Offer),
            ExactXRemovalInAGameTests.Name, Citation, "spell.Targets[0]", Slot,
            typeof(ExactXRemovalWireTests), nameof(ExactXRemovalWireTests.TaxLowersThePayableXOnTheClientPrompt), [4],
            ["Sphere of Resistance", "Ornithopter"]),
        new(new("targeted-removal-spell", "target/exact count", "copy", ReadTime.Resolve),
            ExactXRemovalInAGameTests.Name, Citation, "spell.Targets[0]", Slot,
            typeof(ExactXRemovalInAGameTests), nameof(ExactXRemovalInAGameTests.ACopyKeepsXAndTakesExactlyTwoNewTargets), [4],
            ["Twincast", "Ornithopter"]),
    ];
}
