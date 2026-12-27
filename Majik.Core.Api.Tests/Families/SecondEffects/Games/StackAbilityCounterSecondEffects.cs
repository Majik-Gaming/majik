using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class StackAbilityCounterSecondEffects : ISecondEffectGames
{
    private const string Reader = "spell-instruction";
    private const string Role = "target/stack entry";
    private const string Card = CounterAbilityInAGameTests.AbilityCounter;
    private const string Citation = "family:spell-instruction(counter;counter target activated or triggered ability)";
    private const string Slot = "spell.Targets[0]";
    private const string ModalReader = "modal-spell";
    private const string ModalCitation = "family:modal-spell(one-or-more;spell-instruction~Counter target spell"
        + "|spell-instruction~Counter target activated or triggered ability|spell-instruction~Return target nonland permanent to its owner's hand"
        + "|spell-instruction~Create a token that's a copy of target creature you control|spell-instruction~Target player draws a card)";
    private const string ModalSlot = "spell.Effect.Modes[1].Targets[0]";
    private static readonly StackObjectSelector Ability = new(StackObjectKind.Ability);
    private static readonly TargetSpec Spec = new(Ability, 1, 1, TargetRules.None) { Description = "target activated or triggered ability" };

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Reader, Role, "entry identity", ReadTime.Resolve), Card, Citation, Slot,
            Spec,
            typeof(CounterAbilityInAGameTests), nameof(CounterAbilityInAGameTests.StifleCountersAnEntersAbilityAfterItsSourceLeaves),
            [4], [CounterAbilityGame.DrawSource, "Shock"]),
        Copy(ReadTime.Offer),
        Copy(ReadTime.Resolve),
        new(new(ModalReader, Role, "entry identity", ReadTime.Resolve), CounterAbilityInAGameTests.Epiphany, ModalCitation, ModalSlot,
            Spec, typeof(CounterAbilityInAGameTests), nameof(CounterAbilityInAGameTests.EpiphanyResolvesOnlyForItsRemainingTargets),
            [false], [Card, CounterAbilityGame.DrawSource, "Shock"]),
        ModalCopy(ReadTime.Offer),
        ModalCopy(ReadTime.Resolve),
    ];

    private static SecondEffectGame Copy(ReadTime time) =>
        new(new(Reader, Role, "copy", time), Card, Citation, Slot + ".Filter", Ability,
            typeof(CounterAbilityInAGameTests), nameof(CounterAbilityInAGameTests.ACopyOfAnActivationCanBeCounteredIndependentlyOfItsOriginal),
            [], [CounterAbilityGame.PumpSource]);

    private static SecondEffectGame ModalCopy(ReadTime time) =>
        new(new(ModalReader, Role, "copy", time), CounterAbilityInAGameTests.Epiphany, ModalCitation, ModalSlot + ".Filter", Ability,
            typeof(CounterAbilityInAGameTests), nameof(CounterAbilityInAGameTests.AnEpiphanyCopyCanChooseAnAbilityCopyAndKeepItsDrawTarget),
            [], [CounterAbilityGame.PumpSource, ScenarioKit.SpellCopier]);
}
