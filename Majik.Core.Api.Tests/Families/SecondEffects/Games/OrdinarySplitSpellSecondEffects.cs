using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class OrdinarySplitSpellSecondEffects : ISecondEffectGames
{
    private const string Pair = OrdinarySplitSpellsInAGameTests.Expansion;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(InstructionSpellFamily.FamilyName, "target/stack spell", "ManaValue", ReadTime.Offer),
            Pair, "family:spell-instruction(copy-target-spell;copy target instant or sorcery spell with mana value 4 or less. You may choose new targets for the copy)",
            "spell.Targets[0].Filter.Filter.B", SpellFilter(),
            typeof(OrdinarySplitSpellsInAGameTests),
            nameof(OrdinarySplitSpellsInAGameTests.ExpansionCopiesTheHalfManaValueFourAndRetargetsBothInstructions),
            [4], ["Blaze", "Young Pyromancer"]),
        new(new(OrderedStepsSpellFamily.FamilyName, "operand/announced X", "copy", ReadTime.Resolve),
            Pair, "family:ordered-steps-spell(Explosion deals X damage to any target. Target player draws X cards)",
            "spell.Effect.Steps[0].Amount", QuantityDef.AnnouncedX,
            typeof(OrdinarySplitSpellsInAGameTests),
            nameof(OrdinarySplitSpellsInAGameTests.ExplosionCopyKeepsXWhenTheOriginalReturnsToHand),
            [4], ["Narset's Reversal"]),
    ];

    private static ObjectFilter SpellFilter() =>
        ((SpellSelector)StackTargetPhrase.ReadSpell("target instant or sorcery spell with mana value 4 or less")!.Filter).Filter;
}
