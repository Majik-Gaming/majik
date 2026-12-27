using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackHistoryExileSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(attack-history-exile;Battlefront — Whenever you attack^ exile the top X cards of your library^ "
        + "where X is the number of opponents you attacked this turn. Until the end of your next turn^ you may play those cards.)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", "operand/attack history", "departed opponent", ReadTime.Resolve),
            AttackHistoryExileInAGameTests.Worf, Citation, "ability[0].Effect.Count", new QuantityDef.OpponentsAttackedThisTurn(),
            typeof(AttackHistoryExileInAGameTests),
            nameof(AttackHistoryExileInAGameTests.RepeatedAttacksCountDepartedOpponentsAndStopAtTheEndOfTheLibrary),
            [5, 4], ["Grizzly Bears"]),
    ];
}
