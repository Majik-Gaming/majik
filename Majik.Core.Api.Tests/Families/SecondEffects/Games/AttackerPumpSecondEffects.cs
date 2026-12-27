using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackerPumpSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(" + AttackerPumpRow.Name + ";"
        + AttackerPumpInAGameTests.Head + "^ " + AttackerPumpInAGameTests.Shared + ".)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", OtherAttackingCreaturesSharingTypeReads.Role, "Subtypes", ReadTime.Resolve),
            "Shared Animosity", Citation, "ability[0].Effect.Power", new QuantityDef.OtherAttackingCreaturesSharingType(),
            typeof(AttackerPumpInAGameTests), nameof(AttackerPumpInAGameTests.OnlyCreatureSubtypesCountIncludingEveryCreatureType),
            [], ["Universal Automaton"]),
    ];
}
