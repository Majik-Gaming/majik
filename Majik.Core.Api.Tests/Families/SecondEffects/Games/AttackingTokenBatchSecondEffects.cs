using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackingTokenBatchSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = "family:triggered(watched-event;Battlefront \u2014 Whenever you attack^ "
        + AttackingTokenBatchInAGameTests.Words.Replace(',', '^') + ".)";

    private static readonly EffectDef.CreateCreatureTokens Batch =
        new(new QuantityDef.OpponentsAttackedThisTurn(), 2, 1, ManaColor.Red,
            Seq.Of(CardSubtype.Klingon, CardSubtype.Warrior), Seq.Of("Haste")) { TappedAndAttacking = true };

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("departed opponent", nameof(AttackingTokenBatchInAGameTests.LaterCombatsCountDistinctAttacksEvenAfterAnOpponentLeaves),
            [], "Grizzly Bears"),
        Game("creation replacement", nameof(AttackingTokenBatchInAGameTests.ADeclarationMakesOneReplaceableBatchThatCanBeBlocked),
            [2], "Parallel Lives"),
    ];

    private static SecondEffectGame Game(string property, string method, object[] row, string helper) =>
        new(new("triggered", "attack history tokens", property, ReadTime.Resolve), AttackingTokenBatchInAGameTests.Rite,
            Citation, "ability[0].Effect", Batch, typeof(AttackingTokenBatchInAGameTests), method, row, [helper]);
}
