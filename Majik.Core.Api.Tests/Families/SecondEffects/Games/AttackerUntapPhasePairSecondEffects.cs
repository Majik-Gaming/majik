using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackerUntapPhasePairSecondEffects : ISecondEffectGames
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private static string Citation => $"family:{Family}({AttackerUntapPhasePairSpellGame.Partition};"
        + AttackerUntapPhasePairSpellGame.Words.Replace(",", "%2C", StringComparison.Ordinal) + ")";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "operand/earlier attackers", "declaration and object identity", ReadTime.Resolve),
            "Relentless Assault", Citation, "spell.Effect.Steps[0].Who",
            new Affected.CreaturesThatAttackedThisTurn(), typeof(AttackerUntapPhasePairInAGameTests),
            nameof(AttackerUntapPhasePairInAGameTests.DeclaredAttackersUntapBeforeTheAdditionalCombat),
            ["Relentless Assault", 4], ["Hill Giant", "Grizzly Bears", "Memnite"]),
    ];
}
