using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackedOpponentsReductionSecondEffects : ISecondEffectGames
{
    private const string Family = OwnSpellCostFamily.FamilyName;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "spell/cost history", "distinct opponents attacked", ReadTime.Pay),
            AttackedOpponentsReductionLineGames.FastForward, $"family:{Family}(This spell costs {{1}} less to cast for each opponent you attacked this turn.)", "ability[0].Quantity",
            new QuantityDef.OpponentsAttackedThisTurn(), typeof(AttackedOpponentsReductionLineGames),
            nameof(AttackedOpponentsReductionLineGames.AttackingThenCastingWithAnotherReducer), [4],
            ["Goblin Electromancer", "Grizzly Bears"]),
    ];
}
