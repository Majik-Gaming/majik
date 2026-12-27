using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackedOpponentsReductionSecondEffects : ISecondEffectGames
{
    private const string Family = AttackedOpponentsReductionFamily.FamilyName;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "spell/cost history", "distinct opponents attacked", ReadTime.Pay),
            AttackedOpponentsReductionLineGames.FastForward, $"family:{Family}(1)", "ability[0].Amount",
            new CostAmount.OpponentsAttackedThisTurn(), typeof(AttackedOpponentsReductionLineGames),
            nameof(AttackedOpponentsReductionLineGames.AttackingThenCastingWithAnotherReducer), [4],
            ["Goblin Electromancer", "Grizzly Bears"]),
    ];
}
