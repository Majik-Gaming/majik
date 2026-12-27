using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class InsertedCombatUntapSecondEffects : ISecondEffectGames
{
    private const string Family = InstructionSpellFamily.FamilyName;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "operand/inserted combat", "phase identity", ReadTime.Event),
            InsertedCombatUntapInAGameTests.WorldAtWar,
            $"family:{Family}({InsertedCombatUntapSpellGame.Partition};{InsertedCombatUntapSpellGame.Words.Replace(",", "%2C", StringComparison.Ordinal)})",
            "spell.Effect", new EffectDef.AdditionalCombatAfterSecondMain(new Affected.CreaturesThatAttackedThisTurn()),
            typeof(InsertedCombatUntapInAGameTests),
            nameof(InsertedCombatUntapInAGameTests.UntapReadsCurrentObjectsWhenTheTriggerResolves), [],
            ["Hill Giant", "Grizzly Bears", "Memnite"]),
    ];
}
