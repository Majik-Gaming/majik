using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CopyNextInstantOrSorcerySecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(InstructionSpellFamily.FamilyName, "operand/next instant or sorcery cast", "last known information", ReadTime.Resolve),
            "Doublecast",
            $"family:{InstructionSpellFamily.FamilyName}({CopyNextInstantOrSorceryGame.Partition};{CopyNextInstantOrSorceryGame.Instruction.Replace(",", "%2C", StringComparison.Ordinal)})",
            "spell.Effect", new EffectDef.CopyNextInstantOrSorcery(), typeof(NextCastCopyInAGameTests),
            nameof(NextCastCopyInAGameTests.TwoRegistrationsWaitForTheSameCastAndOneCopiesItAfterItIsCountered),
            [4], ["Blaze", "Counterspell", "Disallow"]),
    ];
}
